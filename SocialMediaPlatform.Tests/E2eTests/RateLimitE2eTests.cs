using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using SocialMediaPlatform.Tests.E2eSupport;

namespace SocialMediaPlatform.Tests.E2eTests;

// Same app as ApiFactory, but with a tiny login limit so the limiter can be hit quickly.
// The limits are read from configuration at request time, so this override wins over
// the high values ApiFactory sets for every other test.
public class LowAuthLimitApiFactory : ApiFactory
{
    public const int AuthLimit = 3;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RATE_LIMIT_AUTH_PER_MINUTE"] = AuthLimit.ToString()
            }));
    }
}

public class RateLimitE2eTests : IClassFixture<LowAuthLimitApiFactory>
{
    private readonly LowAuthLimitApiFactory _app;

    public RateLimitE2eTests(LowAuthLimitApiFactory app) => _app = app;

    [Fact]
    public async Task Login_OverTheLimit_Returns429_WithRetryAfter()
    {
        // Arrange
        var client = _app.CreateHttpsClient();
        var attempt = new { email = "nobody@example.com", password = "wrong" };

        // Act: use up the allowed attempts (failed logins count too, that's the point), then one more.
        for (var i = 0; i < LowAuthLimitApiFactory.AuthLimit; i++)
        {
            var allowed = await client.PostAsJsonAsync("/api/auth/login", attempt);
            allowed.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        var blocked = await client.PostAsJsonAsync("/api/auth/login", attempt);

        // Assert: rejected before reaching the controller, with a hint when to retry.
        blocked.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        blocked.Headers.RetryAfter.Should().NotBeNull();
    }
}
