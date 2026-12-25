using IncidentCopilot.Api;
using Xunit;

namespace IncidentCopilot.IntegrationTests;

public class LoopbackGuardTests
{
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
}
