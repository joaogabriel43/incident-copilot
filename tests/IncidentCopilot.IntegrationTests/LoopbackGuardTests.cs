using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using IncidentCopilot.Api;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace IncidentCopilot.IntegrationTests;

public partial class LoopbackGuardTests
{
    [GeneratedRegex(@"Now listening on:\s*(https?://\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex ListeningOnRegex();

    [Theory]
    [InlineData("http://127.0.0.1:5080")]
    [InlineData("http://localhost:5080")]
    [InlineData("http://[::1]:5080")]
    [InlineData("http://127.0.0.1:5080;http://localhost:5081")]
    public void Accepts_loopback_urls(string urls)
    {
        var ex = Record.Exception(() => LoopbackGuard.ValidateUrls([urls]));
        Assert.Null(ex);
    }

    [Theory]
    [InlineData("http://0.0.0.0:5080")]
    [InlineData("http://*:5080")]
    [InlineData("http://+:5080")]
    [InlineData("http://192.168.1.10:5080")]
    [InlineData("")]
    public void Rejects_non_loopback_or_wildcard_urls(string urls)
    {
        Assert.Throws<InvalidOperationException>(() => LoopbackGuard.ValidateUrls([urls]));
    }

    [Fact]
    public void ValidateConfiguration_rejects_kestrel_endpoints_and_port_env_vars()
    {
        var kestrelBad = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Urls"] = "http://127.0.0.1:5080",
                ["Kestrel:Endpoints:Http:Url"] = "http://0.0.0.0:5080"
            })
            .Build();
        Assert.Throws<InvalidOperationException>(() => LoopbackGuard.ValidateConfiguration(kestrelBad));

        var httpPorts = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["HTTP_PORTS"] = "5099" })
            .Build();
        Assert.Throws<InvalidOperationException>(() => LoopbackGuard.ValidateConfiguration(httpPorts));

        var httpsPorts = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["HTTPS_PORTS"] = "5443" })
            .Build();
        Assert.Throws<InvalidOperationException>(() => LoopbackGuard.ValidateConfiguration(httpsPorts));
    }

    [Theory]
    [InlineData("ASPNETCORE_URLS", "http://0.0.0.0:0")]
    [InlineData("Kestrel__Endpoints__Http__Url", "http://0.0.0.0:0")]
    [InlineData("ASPNETCORE_HTTP_PORTS", "5099")]
    [InlineData("ASPNETCORE_HTTPS_PORTS", "5443")]
    public async Task Real_api_startup_fails_closed_for_non_loopback_or_port_bindings(string envKey, string envVal)
    {
        var ct = TestContext.Current.CancellationToken;
        var (exitCode, output) = await RunApiProcessUntilExitAsync(
            new Dictionary<string, string?> { [envKey] = envVal },
            TimeSpan.FromSeconds(20),
            ct);

        Assert.NotEqual(0, exitCode);
        Assert.Contains("Refusing to", output, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Urls", "http://127.0.0.1:0", false)]
    [InlineData("ASPNETCORE_URLS", "http://127.0.0.1:0", true)]
    [InlineData("Kestrel__Endpoints__Http__Url", "http://127.0.0.1:0", true)]
    public async Task Real_api_startup_binds_effective_loopback_address_and_serves_health(
        string envKey,
        string envVal,
        bool clearUrls)
    {
        var ct = TestContext.Current.CancellationToken;
        var env = new Dictionary<string, string?> { [envKey] = envVal };
        if (clearUrls)
        {
            env["Urls"] = string.Empty;
        }

        var (process, listeningUrl, output) = await StartApiProcessAndWaitForListeningUrlAsync(
            env,
            TimeSpan.FromSeconds(25),
            ct);

        try
        {
            Assert.NotNull(listeningUrl);
            var uri = new Uri(listeningUrl);
            var isLoopback = string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
                || (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip));
            Assert.True(isLoopback,
                $"Expected loopback effective address, got '{listeningUrl}'. Output:\n{output}");

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var resp = await http.GetAsync($"{listeningUrl.TrimEnd('/')}/health", ct);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
            process.Dispose();
        }
    }

    private static string ResolveApiDllPath()
    {
        var apiAssembly = typeof(Program).Assembly;
        return apiAssembly.Location;
    }

    private static string ResolveDotnetPath()
    {
        var envRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(envRoot))
        {
            var candidate = Path.Combine(envRoot, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "dotnet";
    }

    private static ProcessStartInfo BuildApiStartInfo(IReadOnlyDictionary<string, string?> overrides)
    {
        var apiDll = ResolveApiDllPath();
        var psi = new ProcessStartInfo(ResolveDotnetPath(), $"\"{apiDll}\"")
        {
            WorkingDirectory = Path.GetDirectoryName(apiDll)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        // Ensure host env vars do not leak unexpectedly into the child process.
        psi.Environment.Remove("ASPNETCORE_URLS");
        psi.Environment.Remove("ASPNETCORE_HTTP_PORTS");
        psi.Environment.Remove("ASPNETCORE_HTTPS_PORTS");
        psi.Environment.Remove("Kestrel__Endpoints__Http__Url");
        psi.Environment.Remove("Urls");

        foreach (var (k, v) in overrides)
        {
            if (v is null)
            {
                psi.Environment.Remove(k);
            }
            else
            {
                psi.Environment[k] = v;
            }
        }

        return psi;
    }

    private static async Task<(int ExitCode, string Output)> RunApiProcessUntilExitAsync(
        IReadOnlyDictionary<string, string?> overrides,
        TimeSpan timeout,
        CancellationToken ct)
    {
        using var process = new Process { StartInfo = BuildApiStartInfo(overrides) };
        var buffer = new StringBuilder();
        var gate = new object();

        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (gate) buffer.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (gate) buffer.AppendLine(e.Data); };

        Assert.True(process.Start(), "Failed to start API process.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
            lock (gate)
            {
                throw new TimeoutException($"API process did not exit within {timeout}. Output:\n{buffer}");
            }
        }

        lock (gate)
        {
            return (process.ExitCode, buffer.ToString());
        }
    }

    private static async Task<(Process Process, string? ListeningUrl, string Output)> StartApiProcessAndWaitForListeningUrlAsync(
        IReadOnlyDictionary<string, string?> overrides,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var process = new Process { StartInfo = BuildApiStartInfo(overrides) };
        var buffer = new StringBuilder();
        var gate = new object();
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);

        void HandleLine(string? line)
        {
            if (line is null) return;
            lock (gate)
            {
                buffer.AppendLine(line);
            }
            var m = ListeningOnRegex().Match(line);
            if (m.Success)
            {
                tcs.TrySetResult(m.Groups[1].Value);
            }
        }

        process.OutputDataReceived += (_, e) => HandleLine(e.Data);
        process.ErrorDataReceived += (_, e) => HandleLine(e.Data);

        Assert.True(process.Start(), "Failed to start API process.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        using var reg = cts.Token.Register(() => tcs.TrySetCanceled());

        string? url = null;
        try
        {
            var exitTask = process.WaitForExitAsync(cts.Token);
            var completed = await Task.WhenAny(tcs.Task, exitTask);
            if (completed == tcs.Task)
            {
                url = await tcs.Task;
            }
        }
        catch (OperationCanceledException)
        {
            // Handled below via url == null
        }

        lock (gate)
        {
            return (process, url, buffer.ToString());
        }
    }
}
