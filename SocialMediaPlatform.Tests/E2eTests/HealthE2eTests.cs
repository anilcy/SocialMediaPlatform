using System.Net;
using SocialMediaPlatform.Tests.E2eSupport;

namespace SocialMediaPlatform.Tests.E2eTests;

// Azure Container Apps probes /health and restarts the app when it fails,
// so this endpoint has to work without a token and actually reach the database.
public class HealthE2eTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _app;

    public HealthE2eTests(ApiFactory app) => _app = app;

    [Fact]
    public async Task Health_WithoutToken_ReturnsHealthy()
    {
        // Arrange
        var client = _app.CreateHttpsClient();

        // Act
        var response = await client.GetAsync("/health");

        // Assert: 200 + "Healthy" means the DbContext check could talk to Postgres.
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("Healthy");
    }
}
